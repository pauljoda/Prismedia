using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Assistant;

/// <summary>Recent means the last week. Zero days selects all retained records.</summary>
public sealed record AssistantActivityQuery(int Days = 7, string? Source = null, bool ChangesOnly = false,
    int Offset = 0, DateTimeOffset? AsOf = null) {
    /// <summary>Validate both model-supplied and interactive filters before consulting history.</summary>
    public bool Valid => Days is >= 0 and <= 3650 && Offset >= 0 &&
        (Source == null || Source.TryDecodeAs<AssistantActivitySource>(out _));
}

/// <summary>Reads caller-visible decisions across conversations and, for admins, background receipts.</summary>
public interface IAssistantActivityReader {
    /// <summary>Returns a bounded page with totals for the selected time window.</summary>
    Task<AssistantActivityPage> ReadAsync(AssistantActivityQuery query, bool hideNsfw, CancellationToken token);
}
