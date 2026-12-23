namespace Prismedia.Domain.Entities;

/// <summary>Closed set of habits an activity review can name. Each one rests on a single measured share.</summary>
public enum ActivityReviewArchetype {
    /// <summary>Starts things late at night.</summary>
    [Code("night-owl")]
    NightOwl,

    /// <summary>Starts things early in the morning.</summary>
    [Code("early-bird")]
    EarlyBird,

    /// <summary>Spends most of the time at the weekend.</summary>
    [Code("weekender")]
    Weekender,

    /// <summary>Spends much of the time with one title.</summary>
    [Code("devotee")]
    Devotee,

    /// <summary>Mostly picks titles never opened before.</summary>
    [Code("explorer")]
    Explorer,

    /// <summary>Finishes nearly everything started.</summary>
    [Code("finisher")]
    Finisher,

    /// <summary>Is active nearly every day.</summary>
    [Code("regular")]
    Regular,

    /// <summary>Splits the time between watching, listening and reading.</summary>
    [Code("all-rounder")]
    AllRounder,

    /// <summary>Mostly watches.</summary>
    [Code("watcher")]
    Watcher,

    /// <summary>Mostly listens.</summary>
    [Code("listener")]
    Listener,

    /// <summary>Mostly reads.</summary>
    [Code("reader")]
    Reader
}
