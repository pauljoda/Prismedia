namespace Prismedia.Domain.Entities;

/// <summary>How the assistant groups activity totals.</summary>
public enum AssistantStatsGroup {
    /// <summary>Episodes count toward their series, tracks toward their artist, and everything else stands for itself.</summary>
    [Code("title")]
    Title,

    /// <summary>Single episodes, tracks, films and books.</summary>
    [Code("item")]
    Item,

    /// <summary>Genres and other tags.</summary>
    [Code("genre")]
    Genre
}
