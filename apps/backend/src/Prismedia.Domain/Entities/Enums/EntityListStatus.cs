namespace Prismedia.Domain.Entities;

/// <summary>Personal viewing, reading or listening progress used to narrow the library.</summary>
public enum EntityListStatus {
    /// <summary>The current user finished the item.</summary>
    [Code("watched")]
    Watched,

    /// <summary>The current user has not started the item.</summary>
    [Code("unwatched")]
    Unwatched,

    /// <summary>The current user can resume the item.</summary>
    [Code("in-progress")]
    InProgress
}
