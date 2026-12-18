using Prismedia.Contracts.Consumption;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Consumption;

/// <summary>Personal activity is always scoped to the signed-in viewer, even for administrators.</summary>
public interface IPersonalActivityService {
    /// <summary>Search the current viewer's visible history, newest first.</summary>
    Task<ConsumptionHistoryResponse> GetHistoryAsync(ConsumptionHistoryQuery query, CancellationToken cancellationToken);

    /// <summary>Set the viewer's dismissal time, or clear it to restore. Returns false for unavailable titles.</summary>
    Task<bool> SetContinueDismissedAsync(Guid entityId, DateTimeOffset? dismissedAt, bool hideNsfw, CancellationToken cancellationToken);
}

/// <summary>Filters for one page of personal history. The lower time bound is inclusive and the upper exclusive.</summary>
public sealed record ConsumptionHistoryQuery(
    DateTimeOffset From,
    DateTimeOffset To,
    EntityKind? Kind,
    ConsumptionEventKind? EventKind,
    bool HideNsfw,
    string? Search,
    int Offset,
    int Limit);
