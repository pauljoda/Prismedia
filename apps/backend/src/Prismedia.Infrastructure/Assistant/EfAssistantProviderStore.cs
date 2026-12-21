using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Assistant;
using Prismedia.Application.Security;
using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Assistant;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;
using Prismedia.Infrastructure.Security;

namespace Prismedia.Infrastructure.Assistant;

/// <summary>A provider connection with its decrypted key, for adapters inside Infrastructure only.</summary>
/// <param name="Id">Provider.</param>
/// <param name="Name">Display name.</param>
/// <param name="Kind">Adapter family.</param>
/// <param name="Endpoint">Base URL, or null for the family default.</param>
/// <param name="ApiKey">Decrypted key, if one is saved.</param>
/// <param name="Enabled">Whether runs may use it.</param>
/// <param name="Egress">Data categories it may receive.</param>
/// <param name="UpdatedAt">Last change, used to key caches.</param>
public sealed record AssistantProviderConnection(
    Guid Id,
    string Name,
    AssistantProviderKind Kind,
    Uri? Endpoint,
    string? ApiKey,
    bool Enabled,
    IReadOnlySet<AssistantEgressCategory> Egress,
    DateTimeOffset UpdatedAt);

/// <summary>
/// Stores provider connections and resolves the model chosen for each kind of work. API keys are
/// encrypted with the shared credential protector and never returned.
/// </summary>
public sealed class EfAssistantProviderStore(PrismediaDbContext db, ProviderCredentialProtector protector, TimeProvider clock, ICurrentUserContext user, ChatGptConnection? chatGpt = null, AssistantMeter? meter = null)
    : IAssistantProviderStore, IAssistantModelResolver {
    /// <summary>Protector purpose key for a provider's API key.</summary>
    private const string ApiKeyPurpose = "assistant-api-key";

    private IQueryable<AssistantProviderRow> Visible() =>
        db.AssistantProviders.AsNoTracking().Where(p => p.Kind != AssistantProviderKind.ChatGpt ||
            user.IsAdmin && user.IsAuthenticated && p.OwnerUserId == user.UserId);

    /// <inheritdoc />
    public async Task<IReadOnlyList<AssistantProviderView>> ListAsync(CancellationToken cancellationToken) {
        var rows = await Visible().OrderBy(row => row.Name).ThenBy(row => row.Id).ToArrayAsync(cancellationToken);
        return rows.Select(ToView).ToArray();
    }

    /// <inheritdoc />
    public async Task<AssistantProviderView?> SaveAsync(Guid? id, AssistantProviderDraft draft, CancellationToken cancellationToken) {
        var now = clock.GetUtcNow();
        if (draft.Kind == AssistantProviderKind.ChatGpt) return null;
        AssistantProviderRow? row;
        if (id is { } existing) {
            row = await db.AssistantProviders.FindAsync([existing], cancellationToken);
            if (row is null || row.Kind == AssistantProviderKind.ChatGpt) return null;
        } else {
            row = new AssistantProviderRow { Id = Guid.CreateVersion7(), CreatedAt = now };
            db.AssistantProviders.Add(row);
        }
        row.Name = draft.Name;
        row.Kind = draft.Kind;
        row.Endpoint = draft.Endpoint?.ToString();
        row.Enabled = draft.Enabled;
        row.EgressJson = JsonSerializer.Serialize(draft.Egress.Select(category => category.ToCode()).Order(StringComparer.Ordinal));
        row.UpdatedAt = now;
        if (draft.ClearApiKey) row.ApiKeyEncrypted = null;
        if (draft.ApiKey is { } apiKey) row.ApiKeyEncrypted = protector.Protect(row.Id, ApiKeyPurpose, apiKey);
        await db.SaveChangesAsync(cancellationToken);
        return ToView(row);
    }

    /// <inheritdoc />
    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken) {
        // Model choices cascade with the provider.
        return await db.AssistantProviders.Where(row => row.Id == id && row.Kind != AssistantProviderKind.ChatGpt).ExecuteDeleteAsync(cancellationToken) > 0;
    }

    /// <summary>Reads one connection with its decrypted key, or null when it does not exist.</summary>
    public async Task<AssistantProviderConnection?> GetConnectionAsync(Guid id, CancellationToken cancellationToken) {
        var row = await Visible().FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        return row is null || row.Kind == AssistantProviderKind.ChatGpt && !row.Enabled ? null : ToConnection(row);
    }

    /// <inheritdoc />
    public async Task<ResolvedAssistantModel?> ResolveAsync(AssistantModelRole role, CancellationToken cancellationToken) {
        if (await db.DisabledAi().AnyAsync(cancellationToken)) return null;
        var choices = await db.AssistantModelAssignments.AsNoTracking().ToDictionaryAsync(row => row.Role, cancellationToken);
        if (!choices.TryGetValue(role, out var choice)) {
            if (AssistantModelRoles.FallbackFor(role) is not { } fallback || !choices.TryGetValue(fallback, out choice)) return null;
        }
        var row = await Visible().FirstOrDefaultAsync(item => item.Id == choice.ProviderId && item.Enabled, cancellationToken);
        if (row is null) return null;
        return Resolve(row, role, choice.Model, new AssistantModelSettings(choice.ReasoningEffort,
            role == AssistantModelRole.Background ? Math.Min(256, choice.MaxOutputTokens ?? 256) : choice.MaxOutputTokens));
    }

    /// <inheritdoc />
    public async Task<ResolvedAssistantModel?> ResolveAsync(AssistantModelRole role, AssistantModelSelection selection, CancellationToken cancellationToken) {
        if (await db.DisabledAi().AnyAsync(cancellationToken)) return null;
        var row = await Visible().FirstOrDefaultAsync(item => item.Id == selection.ProviderId && item.Enabled, cancellationToken);
        if (row is null) return null;
        var roleChoice = await db.AssistantModelAssignments.AsNoTracking().FirstOrDefaultAsync(item => item.Role == role, cancellationToken);
        // A saved admin pick cannot bypass a later demotion or removal from the household menu.
        if (!user.IsAdmin && (roleChoice?.ProviderId != row.Id || roleChoice.Model != selection.Model)
            && !await db.AssistantChatModelOptions.AnyAsync(item => item.ProviderId == row.Id && item.Model == selection.Model, cancellationToken)) return null;
        return Resolve(row, role, selection.Model, new AssistantModelSettings(selection.ReasoningEffort, roleChoice?.MaxOutputTokens));
    }

    private ResolvedAssistantModel? Resolve(AssistantProviderRow row, AssistantModelRole role, string name, AssistantModelSettings settings) {
        var connection = ToConnection(row);
        IAssistantChatModel model;
        if (row.Kind == AssistantProviderKind.ChatGpt) {
            if (chatGpt is null || role != AssistantModelRole.Chat && !row.AllowAutomation) return null;
            model = new ChatGptModel(chatGpt, connection, role, name, settings.ReasoningEffort);
        } else {
            model = ChatClientAssistantModel.Create(connection.Kind, connection.Endpoint, name, connection.ApiKey, settings);
        }
        if (meter != null) model = meter.Wrap(model, connection, role, name);
        return new ResolvedAssistantModel(new AssistantModelProfile(row.Id, row.Name, row.Kind, name, connection.Egress) { ConfigurationRevision = row.UpdatedAt }, model);
    }

    private AssistantProviderConnection ToConnection(AssistantProviderRow row) => new(
        row.Id, row.Name, row.Kind, row.Endpoint is { } text ? new Uri(text) : null,
        row.ApiKeyEncrypted is { } encrypted ? protector.Unprotect(row.Id, ApiKeyPurpose, encrypted, ProviderCredentialProtector.CurrentVersion) : null,
        row.Enabled, Egress(row), row.UpdatedAt);

    internal static HashSet<AssistantEgressCategory> Egress(AssistantProviderRow row) =>
        (JsonSerializer.Deserialize<string[]>(row.EgressJson) ?? [])
            .Select(code => code.TryDecodeAs<AssistantEgressCategory>(out var category) ? category : (AssistantEgressCategory?)null)
            .OfType<AssistantEgressCategory>().ToHashSet();

    private static AssistantProviderView ToView(AssistantProviderRow row) => new(
        row.Id, row.Name, row.Kind.ToCode(), row.Endpoint, row.ApiKeyEncrypted is not null, row.Enabled,
        Egress(row).Select(category => category.ToCode()).Order(StringComparer.Ordinal).ToArray(), row.UpdatedAt,
        row.Kind == AssistantProviderKind.ChatGpt ? row.AllowAutomation : null);
}

/// <summary>Stores the models offered in chat besides the default.</summary>
public sealed class EfAssistantChatModelOptionStore(PrismediaDbContext db, TimeProvider clock) : IAssistantChatModelOptionStore {
    /// <inheritdoc />
    public async Task<IReadOnlyList<(Guid ProviderId, string Model)>> ListAsync(CancellationToken cancellationToken) =>
        (await db.AssistantChatModelOptions.AsNoTracking().OrderBy(row => row.Sort).ThenBy(row => row.Model).ToArrayAsync(cancellationToken))
            .Select(row => (row.ProviderId, row.Model)).ToArray();

    /// <inheritdoc />
    public async Task ReplaceAsync(IReadOnlyList<(Guid ProviderId, string Model)> models, CancellationToken cancellationToken) {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.AssistantChatModelOptions.ExecuteDeleteAsync(cancellationToken);
        var now = clock.GetUtcNow();
        db.AssistantChatModelOptions.AddRange(models.Select((item, index) => new AssistantChatModelOptionRow {
            ProviderId = item.ProviderId, Model = item.Model, Sort = index, CreatedAt = now
        }));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}

/// <summary>Stores the model chosen for each kind of work.</summary>
public sealed class EfAssistantModelAssignmentStore(PrismediaDbContext db, TimeProvider clock, ICurrentUserContext user) : IAssistantModelAssignmentStore {
    /// <inheritdoc />
    public async Task<IReadOnlyList<AssistantModelAssignment>> ListAsync(CancellationToken cancellationToken) {
        var rows = await (from assignment in db.AssistantModelAssignments.AsNoTracking()
            join provider in db.AssistantProviders on assignment.ProviderId equals provider.Id
            where provider.Kind != AssistantProviderKind.ChatGpt || user.IsAdmin && user.IsAuthenticated && provider.OwnerUserId == user.UserId
            select assignment).ToArrayAsync(cancellationToken);
        return rows.Select(row => new AssistantModelAssignment(row.Role, row.ProviderId, row.Model, row.ReasoningEffort, row.MaxOutputTokens)).ToArray();
    }

    /// <inheritdoc />
    public async Task SaveAsync(AssistantModelAssignment assignment, CancellationToken cancellationToken) {
        var row = await db.AssistantModelAssignments.FindAsync([assignment.Role], cancellationToken);
        if (row is null) {
            row = new AssistantModelAssignmentRow { Role = assignment.Role };
            db.AssistantModelAssignments.Add(row);
        }
        row.ProviderId = assignment.ProviderId;
        row.Model = assignment.Model;
        row.ReasoningEffort = assignment.ReasoningEffort;
        row.MaxOutputTokens = assignment.MaxOutputTokens;
        row.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <inheritdoc />
    public Task ClearAsync(AssistantModelRole role, CancellationToken cancellationToken) =>
        db.AssistantModelAssignments.Where(row => row.Role == role).ExecuteDeleteAsync(cancellationToken);
}
