namespace Prismedia.Domain.Entities;

/// <summary>How activity on one kind is told in an activity review.</summary>
public sealed record EntityReviewPolicy {
    #region Static Variables

    /// <summary>A piece of something larger, or a kind that is never consumed. Its activity counts for its ancestors.</summary>
    public static EntityReviewPolicy Part { get; } = new(isRanked: false, isWork: false);

    /// <summary>A piece of something larger that is worth finishing in its own right, such as an episode.</summary>
    public static EntityReviewPolicy FinishablePart { get; } = new(isRanked: false, isWork: false, countsFinishes: true);

    /// <summary>A complete title that other cards refer to by name.</summary>
    public static EntityReviewPolicy Work { get; } = new(isRanked: true, isWork: true);

    /// <summary>A complete title that is itself finished, such as a movie or a book.</summary>
    public static EntityReviewPolicy FinishableWork { get; } = new(isRanked: true, isWork: true, countsFinishes: true);

    /// <summary>A song: ranked by how often it was played, and told through its album everywhere else.</summary>
    public static EntityReviewPolicy Song { get; } = new(isRanked: true, isWork: false, rankedBy: ActivityReviewMeasure.Opened);

    /// <summary>Whoever made the titles below it. Ranked, but never stands in for a title.</summary>
    public static EntityReviewPolicy Creator { get; } = new(isRanked: true, isWork: false, isCreator: true);

    #endregion

    #region Variables

    /// <summary>Whether the kind can have its own ranking.</summary>
    public bool IsRanked { get; }

    /// <summary>Whether the kind is the title a viewer would name, rather than a part, song or creator.</summary>
    public bool IsWork { get; }

    /// <summary>Whether the kind names who made the titles below it.</summary>
    public bool IsCreator { get; }

    /// <summary>Whether finishing one is worth counting. False for songs, which end every few minutes.</summary>
    public bool CountsFinishes { get; }

    /// <summary>Preferred ranking measure, or null to rank by the review's own.</summary>
    public ActivityReviewMeasure? RankedBy { get; }

    /// <summary>Whether single plays are worth counting, as they are for songs.</summary>
    public bool CountsPlays => RankedBy == ActivityReviewMeasure.Opened;

    #endregion

    #region Constructors

    private EntityReviewPolicy(
        bool isRanked,
        bool isWork,
        bool isCreator = false,
        bool countsFinishes = false,
        ActivityReviewMeasure? rankedBy = null) {
        IsRanked = isRanked;
        IsWork = isWork;
        IsCreator = isCreator;
        CountsFinishes = countsFinishes;
        RankedBy = rankedBy;
    }

    #endregion
}
