namespace Prismedia.Contracts.Consumption;

/// <summary>One page of personal history in descending event order, with no household totals.</summary>
public sealed record ConsumptionHistoryResponse(IReadOnlyList<ConsumptionStatisticsEvent> Items, bool HasMore);

/// <summary>Hide or restore a title on Continue without changing any playback or reading position.</summary>
public sealed record ContinueDismissalRequest(bool Dismissed);
