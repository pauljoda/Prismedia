using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Assistant;
using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;
using Prismedia.Infrastructure.Security;

namespace Prismedia.Infrastructure.Assistant;

/// <summary>Stores provider settings. API keys are encrypted with the shared credential protector and never returned.</summary>
public sealed class EfAssistantProviderStore(PrismediaDbContext db, ProviderCredentialProtector protector, TimeProvider clock)
    : IAssistantProviderStore, IAssistantModelResolver {
    /// <summary>Protector purpose key for a provider's API key.</summary>
    private const string ApiKeyPurpose = "assistant-api-key";

    /// <inheritdoc />
    public async Task<IReadOnlyList<AssistantProviderView>> ListAsync(CancellationToken cancellationToken) {
        var rows = await db.AssistantProviders.AsNoTracking()
            .OrderByDescending(row => row.IsDefault).ThenBy(row => row.Name).ThenBy(row => row.Id)
            .ToArrayAsync(cancellationToken);
        return rows.Select(ToView).ToArray();
    }

    /// <inheritdoc />
    public async Task<AssistantProviderView?> SaveAsync(Guid? id, AssistantProviderDraft draft, CancellationToken cancellationToken) {
        var now = clock.GetUtcNow();
        AssistantProviderRow? row;
        if (id is { } existing) {
            row = await db.AssistantProviders.FindAsync([existing], cancellationToken);
            if (row is null) return null;
        } else {
            row = new AssistantProviderRow { Id = Guid.CreateVersion7(), CreatedAt = now };
            db.AssistantProviders.Add(row);
        }
        row.Name = draft.Name;
        row.Kind = draft.Kind;
        row.Endpoint = draft.Endpoint?.ToString();
        row.Model = draft.Model;
        row.VisionModel = draft.VisionModel;
        row.Enabled = draft.Enabled;
        row.EgressJson = JsonSerializer.Serialize(draft.Egress.Select(category => category.ToCode()).Order(StringComparer.Ordinal));
        row.UpdatedAt = now;

        var isOnlyProvider = !await db.AssistantProviders.AnyAsync(other => other.Id != row.Id, cancellationToken);
        row.IsDefault = draft.IsDefault || isOnlyProvider;
        if (row.IsDefault) {
            await foreach (var other in db.AssistantProviders.Where(other => other.Id != row.Id && other.IsDefault).AsAsyncEnumerable().WithCancellation(cancellationToken)) {
                other.IsDefault = false;
            }
        }

        if (draft.ClearApiKey) row.ApiKeyEncrypted = null;
        if (draft.ApiKey is { } apiKey) row.ApiKeyEncrypted = protector.Protect(row.Id, ApiKeyPurpose, apiKey);
        await db.SaveChangesAsync(cancellationToken);
        return ToView(row);
    }

    /// <inheritdoc />
    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken) {
        var row = await db.AssistantProviders.FindAsync([id], cancellationToken);
        if (row is null) return false;
        db.AssistantProviders.Remove(row);
        await db.SaveChangesAsync(cancellationToken);
        if (row.IsDefault && await db.AssistantProviders.OrderBy(other => other.CreatedAt).FirstOrDefaultAsync(cancellationToken) is { } next) {
            next.IsDefault = true;
            await db.SaveChangesAsync(cancellationToken);
        }
        return true;
    }

    /// <inheritdoc />
    public async Task<ResolvedAssistantModel?> ResolveAsync(Guid? providerId, CancellationToken cancellationToken) {
        var query = db.AssistantProviders.AsNoTracking().Where(row => row.Enabled);
        var row = providerId is { } id
            ? await query.FirstOrDefaultAsync(item => item.Id == id, cancellationToken)
            : await query.OrderByDescending(item => item.IsDefault).ThenBy(item => item.CreatedAt).FirstOrDefaultAsync(cancellationToken);
        if (row is null) return null;
        var apiKey = row.ApiKeyEncrypted is { } encrypted
            ? protector.Unprotect(row.Id, ApiKeyPurpose, encrypted, ProviderCredentialProtector.CurrentVersion)
            : null;
        var endpoint = row.Endpoint is { } text ? new Uri(text) : null;
        var model = ChatClientAssistantModel.Create(row.Kind, endpoint, row.Model, apiKey);
        return new ResolvedAssistantModel(new AssistantModelProfile(row.Id, row.Name, row.Kind, row.Model, Egress(row)), model);
    }

    private static HashSet<AssistantEgressCategory> Egress(AssistantProviderRow row) =>
        (JsonSerializer.Deserialize<string[]>(row.EgressJson) ?? [])
            .Select(code => code.TryDecodeAs<AssistantEgressCategory>(out var category) ? category : (AssistantEgressCategory?)null)
            .OfType<AssistantEgressCategory>().ToHashSet();

    private static AssistantProviderView ToView(AssistantProviderRow row) => new(
        row.Id, row.Name, row.Kind.ToCode(), row.Endpoint, row.Model, row.VisionModel, row.ApiKeyEncrypted is not null, row.Enabled, row.IsDefault,
        Egress(row).Select(category => category.ToCode()).Order(StringComparer.Ordinal).ToArray(), row.UpdatedAt);
}
