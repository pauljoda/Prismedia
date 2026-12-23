using Prismedia.Contracts.Consumption;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Consumption.Reviews;

/// <summary>
/// Decides whether one kind of card has enough behind it, and what it says. A rule that cannot be told
/// truthfully tells nothing, so a quiet period gives a shorter review rather than a padded one.
/// </summary>
public abstract class ActivityReviewRule {
    #region Static Variables

    /// <summary>Every rule, in the order the story tells them.</summary>
    public static IReadOnlyList<ActivityReviewRule> Story { get; } = [
        new OpeningReviewRule(),
        new FirstReviewRule(),
        new TotalReviewRule(),
        new TimelineReviewRule(),
        new FavoriteReviewRule(),
        new RankingReviewRule(),
        new MarathonReviewRule(),
        new OnRepeatReviewRule(),
        new PeopleReviewRule(),
        new TagsReviewRule(),
        new FinishedReviewRule(),
        new RevisitedReviewRule(),
        new StreakReviewRule(),
        new BusiestDayReviewRule(),
        new RhythmReviewRule(),
        new DiscoveriesReviewRule(),
        new ComparisonReviewRule(),
        new ArchetypeReviewRule(),
        new SummaryReviewRule()
    ];

    #endregion

    #region Abstract Methods

    /// <summary>The cards this rule can stand behind, usually one or none.</summary>
    public abstract IEnumerable<ActivityReviewCard> Tell(ActivityReviewFacts facts);

    #endregion
}
