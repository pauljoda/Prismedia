namespace Prismedia.Contracts.Assistant;

/// <summary>Recorded outcome of a decision, background check or change, with local navigation targets.</summary>
public sealed record AssistantActivityItem(DateTimeOffset At, string Source, bool Changed, string Title, string Detail,
    Guid? EntityId, string? Kind, Guid? ConversationId, Guid? SeriesId);

/// <summary>Counts over all pages of the selected window, before the changes-only filter.</summary>
public sealed record AssistantActivityCount(string Source, int Total, int Changes);

/// <summary>One chronological page. An explicit cutoff keeps newer work out of subsequent pages.</summary>
public sealed record AssistantActivityPage(DateTimeOffset AsOf, int Days, string? Source, bool ChangesOnly,
    int Offset, int Total, bool IncludesBackground, IReadOnlyList<AssistantActivityCount> Counts, IReadOnlyList<AssistantActivityItem> Items);
